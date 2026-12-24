// <copyright file="ResetCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.Globalization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;

/// <summary>Lets a character begin again.</summary>
public class ResetCharacterAction
{
    /// <summary>Resets a character by the rules of HNMO, or else by those of <see cref="ResetFeaturePlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: the order of the checks, and that health and the like are full afterwards. What the character wears stays, even if
    /// it's too weak for it now. Everything is one change of the stored data, so no save has only a part of it.
    /// </remarks>
    public ValueTask ResetCharacterAsync(Player player) => ResetCharacterAsync(player, false);

    /// <summary>Resets a character.</summary>
    /// <param name="player">The player.</param>
    /// <param name="isFree">Whether it costs nothing by the usual rules.</param>
    /// <returns>The task.</returns>
    /// <remarks>Who has no client never goes back to its characters.</remarks>
    internal static async ValueTask ResetCharacterAsync(Player player, bool isFree)
    {
        if (await player.GameContext.ResetRules.TryResetAsync(player).ConfigureAwait(false))
        {
            return;
        }

        if (ResetFeaturePlugIn.Find(player.GameContext) is not { } feature)
        {
            player.ShowMessage(() => PlayerMessage.ResetNotEnabled);
        }
        else if (feature.Configuration is not { } configuration)
        {
            player.ShowMessage(() => PlayerMessage.ResetNotConfigured);
        }
        else if (await player.RunPersistenceExclusiveAsync(() => TryResetAsync(player, configuration, isFree)).ConfigureAwait(false))
        {
            await ResetSteps.FinishAsync(player, configuration.MoveHome, configuration.LogOut && player is not OfflinePlayer).ConfigureAwait(false);
        }
    }

    private static async ValueTask<bool> TryResetAsync(Player player, ResetConfiguration configuration, bool isFree)
    {
        if (!ResetSteps.IsFree(player) || player is not { SelectedCharacter: { } character, Attributes: { } attributes })
        {
            player.ShowMessage(() => PlayerMessage.CantResetWithOpenedWindows);
            return false;
        }

        if (attributes[Stats.Level] < configuration.RequiredLevel)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.RequiredLevelForReset, configuration.RequiredLevel));
            return false;
        }

        var count = ResetProgressionCalculator.GetNextResetCount((int)attributes[Stats.Resets]);
        if (configuration.ResetLimit > 0 && count > configuration.ResetLimit)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MaximumResetsReached, configuration.ResetLimit));
            return false;
        }

        var price = isFree ? 0 : ResetProgressionCalculator.GetRequiredMoney(configuration, count, player.GameContext.Configuration.MaximumInventoryMoney);
        if (player.Money < price)
        {
            return RefusePrice();
        }

        var amount = isFree ? 0 : ResetProgressionCalculator.GetRequiredItems(configuration, count);
        if (ResetSteps.SelectItems(player, configuration.RequiredResetItem, amount) is not { } items)
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.NotEnoughItemsForReset, amount, configuration.RequiredResetItem!.Name));
            return false;
        }

        if (await ResetSteps.RefuseLockedAsync(player, items).ConfigureAwait(false))
        {
            return false;
        }

        if (price > 0 && !player.TryRemoveMoney(price))
        {
            return RefusePrice();
        }

        await ResetSteps.TakeAsync(player, items, amount).ConfigureAwait(false);
        var points = ResetProgressionCalculator.GetGrantedPoints(configuration, count, (int)attributes[Stats.PointsPerReset]);
        ResetSteps.SetCount(player, character, count);
        if (configuration.ResetStats)
        {
            ResetSteps.ResetStats(character, attributes);
        }

        character.LevelUpPoints = configuration.ReplacePointsPerReset ? points : (int)Math.Min((long)character.LevelUpPoints + points, int.MaxValue);
        await player.SetLevelAsync(Math.Clamp(configuration.LevelAfterReset, 1, player.GameContext.Leveling.Rules.MaximumLevel), isMaster: false).ConfigureAwait(false);
        player.FillUp();
        await player.SaveProgressAsync().ConfigureAwait(false);
        return true;

        bool RefusePrice()
        {
            player.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.NotEnoughMoneyForReset, price));
            return false;
        }
    }
}
