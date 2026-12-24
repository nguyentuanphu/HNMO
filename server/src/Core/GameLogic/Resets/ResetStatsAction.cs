// <copyright file="ResetStatsAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.Globalization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;

/// <summary>Gives a player the points back which it has spent on its stats.</summary>
public class ResetStatsAction
{
    /// <summary>Resets the stats.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the order of the checks. Everything above the values of a new character comes back, also what came from fruits.</remarks>
    public async ValueTask ResetStatsAsync(Player player)
    {
        if (StatResetFeaturePlugIn.Find(player.GameContext) is not { } feature)
        {
            player.ShowMessage(() => PlayerMessage.StatResetNotEnabled);
        }
        else if (feature.Configuration is not { } configuration)
        {
            player.ShowMessage(() => PlayerMessage.StatResetNotConfigured);
        }
        else if (await player.RunPersistenceExclusiveAsync(() => TryResetAsync(player, configuration)).ConfigureAwait(false))
        {
            await ResetSteps.FinishAsync(player, configuration.MoveHome, configuration.LogOut).ConfigureAwait(false);
        }
    }

    private static async ValueTask<bool> TryResetAsync(Player player, StatResetConfiguration configuration)
    {
        if (!ResetSteps.IsFree(player) || player is not { SelectedCharacter: { } character, Attributes: { } attributes })
        {
            return Refuse(() => PlayerMessage.CantResetStatsWithOpenedWindows);
        }

        if (!player.IsInSafezone)
        {
            return Refuse(() => PlayerMessage.CantResetStatsNotInSafezone);
        }

        if (player.Inventory!.EquippedItems.Any())
        {
            return Refuse(() => PlayerMessage.CantResetStatsWithEquippedItems);
        }

        if (attributes[Stats.Level] < configuration.RequiredLevel)
        {
            return Refuse(() => PlayerMessage.RequiredLevelForStatReset, configuration.RequiredLevel);
        }

        var price = Math.Max(0, configuration.RequiredMoney);
        if (player.Money < price)
        {
            return Refuse(() => PlayerMessage.NotEnoughMoneyForStatReset, price);
        }

        if (ResetSteps.SelectItems(player, configuration.RequiredResetItem, 1) is not { } items)
        {
            return Refuse(() => PlayerMessage.NotEnoughItemsForStatReset, 1, configuration.RequiredResetItem!.Name);
        }

        if (await ResetSteps.RefuseLockedAsync(player, items).ConfigureAwait(false))
        {
            return false;
        }

        if (price > 0 && !player.TryRemoveMoney(price))
        {
            return Refuse(() => PlayerMessage.NotEnoughMoneyForStatReset, price);
        }

        await ResetSteps.TakeAsync(player, items, 1).ConfigureAwait(false);
        character.LevelUpPoints = (int)Math.Min(character.LevelUpPoints + ResetSteps.ResetStats(character, attributes), int.MaxValue);
        var points = character.LevelUpPoints;
        await player.SaveProgressAsync().ConfigureAwait(false);
        player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.StatsResetSuccessfully, points));
        return true;

        bool Refuse(Func<string> getFormat, params object?[] values)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, getFormat(), values));
            return false;
        }
    }
}
