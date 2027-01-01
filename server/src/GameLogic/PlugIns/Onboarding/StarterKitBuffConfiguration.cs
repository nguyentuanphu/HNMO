// <copyright file="StarterKitBuffConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Onboarding;

using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.Missions;

/// <summary>
/// The temporary EXP buff of the starter kit: the effect of an item of the game's data (by default the Seal of Ascension).
/// </summary>
public class StarterKitBuffConfiguration
{
    /// <summary>Gets or sets a value indicating whether the kit gives the buff (off by default on Classic 0.97d).</summary>
    public bool Enabled { get; set; } = DefaultEnabledForSeason(HNMO.Interfaces.HnmoSeasonInstance.IsClassic);

    /// <summary>Returns whether the starter kit EXP buff is enabled by default for the given season.</summary>
    internal static bool DefaultEnabledForSeason(bool isClassic) => !isClassic;

    /// <summary>Gets or sets the group of the item whose effect is given.</summary>
    [Range(0, 15)]
    public short ItemGroup { get; set; } = 13;

    /// <summary>Gets or sets the number of the item whose effect is given.</summary>
    [Range(0, 511)]
    public short ItemNumber { get; set; } = 43;

    /// <summary>Gets or sets how long it lasts, in minutes.</summary>
    [Range(1, 10080)]
    public int Minutes { get; set; } = 60;

    /// <summary>
    /// Finds the effect which an item gives in this realm.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="itemGroup">The group of the item.</param>
    /// <param name="itemNumber">The number of the item.</param>
    /// <returns>The effect; <c>null</c>, if the item is switched off or does nothing, so that the kit leaves the buff out.</returns>
    public static MagicEffectDefinition? FindEffect(GameConfiguration configuration, short itemGroup, short itemNumber)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.Items.FirstOrDefault(d => d.Group == itemGroup && d.Number == itemNumber) is { IsActive: true, ConsumeEffect: { } effect }
               && effect.PowerUpDefinitions.Any(HasBoost)
            ? effect
            : null;
    }

    /// <summary>Determines whether a power-up of an effect changes something.</summary>
    /// <param name="powerUp">The power-up.</param>
    /// <returns><c>true</c>, if it does.</returns>
    internal static bool HasBoost(PowerUpDefinition powerUp) => powerUp.Boost is not null && powerUp.TargetAttribute is not null;
}
