// <copyright file="WarpExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

using System.Globalization;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;

/// <summary>What all ways to another map have in common.</summary>
internal static class WarpExtensions
{
    /// <summary>Gets why the level of a player isn't enough.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requirement">The level which the way needs. Some classes need less.</param>
    /// <returns>The text for the player; <c>null</c> if the level is enough.</returns>
    /// <remarks>Unconfirmed: master levels don't count.</remarks>
    public static string? GetLevelRefusal(this Player player, int requirement)
    {
        var needed = WarpLevelRules.GetEffectiveRequirement(requirement, player.SelectedCharacter?.CharacterClass?.LevelWarpRequirementReductionPercent ?? 0);
        return player.Attributes?[Stats.Level] >= needed ? null : string.Format(CultureInfo.InvariantCulture, PlayerMessage.LevelTooLowToEnterMap, needed);
    }
}
