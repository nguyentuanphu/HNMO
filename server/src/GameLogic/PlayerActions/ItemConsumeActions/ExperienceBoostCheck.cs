// <copyright file="ExperienceBoostCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using HNMO.GameLogic.Attributes;

/// <summary>
/// Keeps the player from wasting a seal which only raises a kind of experience the character doesn't gain: a Master Seal
/// before the master levels, or a normal seal once the character gains master experience.
/// </summary>
internal static class ExperienceBoostCheck
{
    /// <summary>
    /// Checks whether the effect would do nothing for the player, and tells the player why.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="effect">The effect.</param>
    /// <returns><c>True</c>, if the effect must not be started.</returns>
    public static async ValueTask<bool> RefusesAsync(Player player, MagicEffectDefinition effect)
    {
        if (effect.PowerUpDefinitions.Count == 0 || !player.TryGetExperienceKind(out var isMasterExperience))
        {
            return false;
        }

        var uselessRate = isMasterExperience ? Stats.ExperienceRate : Stats.MasterExperienceRate;
        if (effect.PowerUpDefinitions.Any(powerUp => powerUp.TargetAttribute != uselessRate))
        {
            return false;
        }

        await player.ShowLocalizedBlueMessageAsync(isMasterExperience ? nameof(PlayerMessage.BoostOnlyForNormalExperience) : nameof(PlayerMessage.BoostOnlyForMasterExperience)).ConfigureAwait(false);
        return true;
    }
}
