// <copyright file="BotPvpRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Entities;

/// <summary>Which players a bot may attack. It never becomes an outlaw by that.</summary>
public static class BotPvpRules
{
    /// <summary>The kill could come some time after the decision.</summary>
    private static readonly TimeSpan SafetyMargin = TimeSpan.FromSeconds(3);

    /// <summary>Determines whether a bot may attack a player.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="target">The player.</param>
    /// <returns><c>true</c>, if a kill would have no penalty.</returns>
    /// <remarks>Unconfirmed: in a game where players fight, nobody is attacked before it begins.</remarks>
    public static bool IsLegalPvpTarget(Player bot, Player target)
        => bot != target
            && (target.SelectedCharacter?.State >= HeroState.PlayerKiller1stStage
                || (bot.CurrentMiniGame is { AllowPlayerKilling: true } game
                    ? game.IsEventRunning && target.CurrentMiniGame == game
                    : PlayerKilling.IsExemptFromPenalty(bot, target))
                || bot.GameContext.SelfDefense.IsActive(target, bot, SafetyMargin));
}
