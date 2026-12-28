// <copyright file="ResetCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.Globalization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;

/// <summary>Lets a character begin again.</summary>
public class ResetCharacterAction
{
    /// <summary>Resets a character by the rules of HNMO, or else by those of <see cref="ResetFeaturePlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC who does it and tells everything; <c>null</c> without one. Then no window may be open.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// What the character wears stays, even if it's too weak for it now. Everything is one change of the stored data, so no save has
    /// only a part of it.
    /// </remarks>
    public ValueTask ResetCharacterAsync(Player player, NonPlayerCharacter? npc = null) => ResetCharacterAsync(player, npc, false);

    /// <summary>Resets a character.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC who does it; <c>null</c> without one.</param>
    /// <param name="isFree">Whether it costs nothing by the usual rules.</param>
    /// <returns>The task.</returns>
    /// <remarks>Who has no client never goes back to its characters.</remarks>
    internal static async ValueTask ResetCharacterAsync(Player player, NonPlayerCharacter? npc, bool isFree)
    {
        if (await player.GameContext.ResetRules.TryResetAsync(player, npc).ConfigureAwait(false)
            || PlugIns.CatchupLevelCapPlugIn.ShouldBlockReset(player))
        {
            return;
        }

        if (ResetFeaturePlugIn.Find(player.GameContext) is not { } feature)
        {
            ResetSteps.Tell(player, npc, () => PlayerMessage.ResetNotEnabled);
        }
        else if (await player.RunPersistenceExclusiveAsync(() => TryResetAsync(player, feature.Configuration, npc, isFree)).ConfigureAwait(false)
            && feature.Configuration is { } configuration)
        {
            await ResetSteps.FinishAsync(player, configuration.MoveHome, configuration.LogOut && player is not OfflinePlayer).ConfigureAwait(false);
        }
    }

    private static async ValueTask<bool> TryResetAsync(Player player, ResetConfiguration? configuration, NonPlayerCharacter? npc, bool isFree)
    {
        if (npc is null && !ResetSteps.IsFree(player))
        {
            return Refuse(() => PlayerMessage.CantResetWithOpenedWindows);
        }

        if (player is not { SelectedCharacter: { } character, Attributes: { } attributes })
        {
            return Refuse(() => PlayerMessage.NotEnteredTheGame);
        }

        if (configuration is null)
        {
            return Refuse(() => PlayerMessage.ResetNotConfigured);
        }

        if (attributes[Stats.Level] < configuration.RequiredLevel)
        {
            return Refuse(() => PlayerMessage.RequiredLevelForReset, configuration.RequiredLevel);
        }

        var count = ResetProgressionCalculator.GetNextResetCount((int)attributes[Stats.Resets]);
        if (configuration.ResetLimit is > 0 and var limit && count > limit)
        {
            return Refuse(() => PlayerMessage.MaximumResetsReached, limit);
        }

        var amount = isFree ? 0 : ResetProgressionCalculator.GetRequiredItems(configuration, count);
        if (ResetSteps.SelectItems(player, configuration.RequiredResetItem, amount) is not { } items)
        {
            return Refuse(() => PlayerMessage.NotEnoughItemsForReset, amount, configuration.RequiredResetItem!.Name);
        }

        var price = isFree ? 0 : ResetProgressionCalculator.GetRequiredMoney(configuration, count, player.GameContext.Configuration.MaximumInventoryMoney);
        if (player.Money < price)
        {
            return Refuse(() => PlayerMessage.NotEnoughMoneyForReset, price);
        }

        if (await ResetSteps.RefuseLockedAsync(player, items).ConfigureAwait(false))
        {
            return false;
        }

        if (price > 0 && !player.TryRemoveMoney(price))
        {
            return Refuse(() => PlayerMessage.NotEnoughMoneyForReset, price);
        }

        await ResetSteps.TakeAsync(player, items, amount).ConfigureAwait(false);
        var points = ResetProgressionCalculator.GetGrantedPoints(configuration, count, (int)attributes[Stats.PointsPerReset]);
        ResetSteps.SetCount(player, character, count);
        character.LevelUpPoints = configuration.ReplacePointsPerReset ? points : (int)Math.Min((long)character.LevelUpPoints + points, int.MaxValue);
        if (configuration.ResetStats)
        {
            ResetSteps.ResetStats(character, attributes);
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
        }

        await player.SetLevelAsync(Math.Clamp(configuration.LevelAfterReset, 1, player.GameContext.Leveling.Rules.MaximumLevel), isMaster: false).ConfigureAwait(false);
        await player.SaveProgressAsync().ConfigureAwait(false);
        PlugIns.CatchupLevelCapPlugIn.RecordResetCompleted(player, count);
        return true;

        bool Refuse(Func<string> getFormat, params object?[] values)
        {
            ResetSteps.Tell(player, npc, () => string.Format(CultureInfo.InvariantCulture, getFormat(), values));
            return false;
        }
    }
}
