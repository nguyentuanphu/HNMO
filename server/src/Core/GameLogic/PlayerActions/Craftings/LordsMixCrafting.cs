// <copyright file="LordsMixCrafting.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Craftings;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.NPC;

/// <summary>Executes the castle owner's Lord's Mix, honoring realm enablement, ownership, and per-period limits.</summary>
/// <param name="settings">The settings.</param>
/// <remarks>
/// Conservative defaults: both <see cref="CraftingResult.Success"/> and <see cref="CraftingResult.Failed"/> count toward
/// <see cref="CastleSiegeConfiguration.LordsMixLimit"/>; a limit &lt;= 0 means unlimited. A <see cref="LordsMixLimitPeriod.SiegeCycle"/>
/// resets after <see cref="SiegeCycleDays"/> days.
/// </remarks>
public class LordsMixCrafting(SimpleCraftingSettings settings) : SimpleItemCraftingHandler(settings), IItemCraftingHandler
{
    /// <summary>The default duration of a siege cycle period in days.</summary>
    public const int SiegeCycleDays = 7;

    /// <summary>Determines whether the current Lord's Mix period counter has expired.</summary>
    /// <param name="countDateUtc">The UTC timestamp when the current period started.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="period">The configured limit period.</param>
    /// <returns><c>true</c> if the counter should reset for a new period.</returns>
    public static bool IsPeriodExpired(DateTime? countDateUtc, DateTime utcNow, LordsMixLimitPeriod period)
    {
        if (countDateUtc is not { } startedUtc)
        {
            return true;
        }

        return period switch
        {
            LordsMixLimitPeriod.Day => startedUtc.Date < utcNow.Date,
            LordsMixLimitPeriod.SiegeCycle => (utcNow - startedUtc) >= TimeSpan.FromDays(SiegeCycleDays),
            _ => startedUtc.Date < utcNow.Date,
        };
    }

    /// <inheritdoc />
    async ValueTask<(CraftingResult Result, Item? Item)> IItemCraftingHandler.DoMixAsync(Player player, byte socketSlot)
        => await this.DoMixAsync(player, socketSlot).ConfigureAwait(false);

    /// <summary>Validates Lord's Mix eligibility, executes the mix, and updates the per-period usage counter.</summary>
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
        var data = await LoadCastleSiegeDataAsync(player).ConfigureAwait(false);
        if (data is not { IsOccupied: true, OwnerGuildId: { } ownerGuildId })
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        if (!await IsOwnerGuildMemberAsync(player, ownerGuildId).ConfigureAwait(false))
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        var periodExpired = IsPeriodExpired(data.LordsMixCountDate, utcNow, config.LordsMixLimitPeriod);
        var currentCount = periodExpired ? 0 : data.LordsMixCount;
        if (config.LordsMixLimit > 0 && currentCount >= config.LordsMixLimit)
        {
            return (CraftingResult.IncorrectMixItems, null);
        }

        var (result, item) = await base.DoMixAsync(player, socketSlot).ConfigureAwait(false);
        if (result is CraftingResult.Success or CraftingResult.Failed)
        {
            await IncrementUsageAsync(player, utcNow, config.LordsMixLimitPeriod).ConfigureAwait(false);
        }

        return (result, item);
    }

    private static async ValueTask<CastleSiegeData?> LoadCastleSiegeDataAsync(Player player)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, player.GameContext.Configuration);
        return (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
    }

    private static async ValueTask<bool> IsOwnerGuildMemberAsync(Player player, Guid ownerGuildId)
    {
        if (player.GuildStatus is not { GuildId: var guildId } || guildId == 0)
        {
            return false;
        }

        if (player.GameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return false;
        }

        return await guilds.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false) == ownerGuildId;
    }

    private static async ValueTask IncrementUsageAsync(Player player, DateTime utcNow, LordsMixLimitPeriod period)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegeData), false, player.GameContext.Configuration);
        var data = (await context.GetAsync<CastleSiegeData>().ConfigureAwait(false)).FirstOrDefault();
        if (data is null)
        {
            return;
        }

        if (IsPeriodExpired(data.LordsMixCountDate, utcNow, period))
        {
            data.LordsMixCount = 1;
            data.LordsMixCountDate = utcNow;
        }
        else
        {
            data.LordsMixCount++;
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}
