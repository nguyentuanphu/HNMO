// <copyright file="BotFairnessRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;

/// <summary>The rules which keep bots from taking something away from players.</summary>
/// <remarks>Missing: everything else about the bots; it comes with them.</remarks>
public static class BotFairnessRules
{
    /// <summary>Determines whether bots count in the shown number of players.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c>, if they do. That's also so without any settings.</returns>
    public static bool ShouldIncludeBotsInLoadIndicators(IGameContext? gameContext)
        => gameContext is null || BotFeaturePlugIn.GetConfiguration(gameContext)?.IncludeBotsInLoadIndicators is not false;

    /// <summary>Determines whether a player is a bot.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsBot(Player? player) => player?.Account?.IsBot is true;

    /// <summary>Determines whether bots leave a kind of monster to the players.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="definition">The kind of monster.</param>
    /// <returns><c>true</c>, if they do.</returns>
    /// <remarks>Missing: the bosses of the world, and the golden monsters which don't have that in their name. Unconfirmed: without settings, it's forbidden.</remarks>
    public static bool IsForbiddenBossOrGoldenMonster(IGameContext? gameContext, MonsterDefinition? definition)
        => (gameContext is null || BotFeaturePlugIn.GetConfiguration(gameContext)?.ForbidBossAndGoldenTargets is not false)
            && definition?.Designation.ToString()?.Contains("Golden", StringComparison.OrdinalIgnoreCase) is true;

    /// <summary>Determines whether a character may attack a kind of monster. Only bots are restricted.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The kind of monster.</param>
    /// <returns><c>true</c>, if it may.</returns>
    public static bool IsTargetAllowedForBot(Player? player, MonsterDefinition? definition) => !IsBot(player) || !IsForbiddenBossOrGoldenMonster(player!.GameContext, definition);
}
