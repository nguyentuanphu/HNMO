// <copyright file="CastleSiegeContextResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.GameLogic.PlugIns;

/// <summary>
/// Resolves the Castle Siege context which belongs to a player.
/// </summary>
internal static class CastleSiegeContextResolver
{
    /// <summary>
    /// Gets the initialized Castle Siege context of a player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The context, or <see langword="null"/> when Castle Siege is not active.</returns>
    internal static CastleSiegeContext? GetContext(Player player) => GetPlugIn(player)?.GetContext(player.GameContext);

    /// <summary>
    /// Gets the active Castle Siege plug-in of the game of a player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The plug-in, or <see langword="null"/> when it isn't active.</returns>
    internal static CastleSiegePlugIn? GetPlugIn(Player player) => GetPlugIn(player.GameContext);

    /// <summary>
    /// Gets the active Castle Siege plug-in of a game.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The plug-in, or <see langword="null"/> when it isn't active.</returns>
    internal static CastleSiegePlugIn? GetPlugIn(IGameContext gameContext)
    {
        return gameContext.PlugInManager
            .GetActivePlugInsOf<IPeriodicTaskPlugIn>()
            .OfType<CastleSiegePlugIn>()
            .FirstOrDefault();
    }
}
