// <copyright file="BotFairnessRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>The rules which keep bots from taking something away from players.</summary>
/// <remarks>Missing: everything else about the bots; it comes with them.</remarks>
public static class BotFairnessRules
{
    /// <summary>Determines whether bots count in the shown number of players.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c>, if they do. That's also so without any settings.</returns>
    public static bool ShouldIncludeBotsInLoadIndicators(IGameContext? gameContext)
        => gameContext is null || BotFeaturePlugIn.GetConfiguration(gameContext)?.IncludeBotsInLoadIndicators is not false;
}
