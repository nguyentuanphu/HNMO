// <copyright file="BotResetHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Resets;

/// <summary>Lets bots reset like players do.</summary>
/// <remarks>Unconfirmed: a bot which has to pay waits until it can, and none resets in an event.</remarks>
public static class BotResetHandler
{
    /// <summary>Determines whether a bot could reset now.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it could.</returns>
    public static bool IsResetDue(BotPlayer bot)
    {
        var game = bot.GameContext;
        if (ResetFeaturePlugIn.Find(game)?.Configuration is not { } settings
            || bot is not { CurrentMiniGame: null, Attributes: { } attributes }
            || attributes[Stats.Level] < settings.RequiredLevel)
        {
            return false;
        }

        var count = ResetProgressionCalculator.GetNextResetCount((int)attributes[Stats.Resets]);
        return (settings.ResetLimit is not > 0 || count <= settings.ResetLimit)
            && (!HasToPay(bot)
                || (bot.Money >= ResetProgressionCalculator.GetRequiredMoney(settings, count, game.Configuration.MaximumInventoryMoney)
                    && ResetSteps.SelectItems(bot, settings.RequiredResetItem, ResetProgressionCalculator.GetRequiredItems(settings, count)) is not null));
    }

    /// <summary>Resets a bot if that's due. Then it spends its new points, and looks for another place to hunt.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it has a reset more.</returns>
    public static async ValueTask<bool> TryResetAsync(BotPlayer bot)
    {
        if (!IsResetDue(bot))
        {
            return false;
        }

        var before = bot.Attributes![Stats.Resets];
        await ResetCharacterAction.ResetCharacterAsync(bot, null, !HasToPay(bot)).ConfigureAwait(false);
        if (bot.Attributes is not { } attributes || attributes[Stats.Resets] <= before)
        {
            return false;
        }

        bot.Navigator.BeginAnew();
        BotSkillProgressionPlugIn.CatchUpPendingProgress(bot);
        return true;
    }

    private static bool HasToPay(BotPlayer bot) => BotFeaturePlugIn.GetConfiguration(bot.GameContext)?.BotsPayResetCosts is true;
}
